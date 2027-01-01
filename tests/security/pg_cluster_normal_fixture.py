"""Reusable labelled lab + independent native oracles for normal CLUSTER Web tests.

No product request or execution in this module. Only fixed synthetic fixtures.
"""
from contextlib import contextmanager
import copy
import json
import os
import secrets

from pg_cluster_missing_key_native import SCHEMA, CASES, SNAPSHOT, PUBLIC_ORACLE, OWNER, inventory


def relation(s, name):
    matches = [r for r in s['relations'] if r['relname'] == name]
    assert len(matches) == 1, 'exact named relation expected'
    return matches[0]


def constraint(s, key):
    matches = [r for r in s['constraints'] if r['conname'] == key]
    assert len(matches) == 1, 'exact named constraint expected'
    return matches[0]


def index(s, key):
    matches = [r for r in s['indexes'] if r['relname'] == key]
    assert len(matches) == 1, 'exact named backing index expected'
    return matches[0]


def strip_key(s, key):
    s = copy.deepcopy(s)
    s['constraints'] = [v for v in s['constraints'] if v['conname'] != key]
    for name in ('relations', 'attrs', 'indexes'):
        s[name] = [v for v in s[name] if v['relname'] != key]
    return s


def rows(s, table):
    return [r[0] for r in s['rows'][table]]


def check_created(source, before, actual, case):
    table, key, type_sql, kind = case
    assert strip_key(before, key) == before, 'selected target key must start absent'
    c, i = constraint(actual, key), index(actual, key)
    sc, si = constraint(source, key), index(source, key)
    assert sc['definition'] == c['definition'] == f'{type_sql} (id)' and c['contype'] == kind
    assert c['convalidated'] and not c['condeferrable'] and not c['condeferred']
    assert c['conrelid'] == relation(actual, table)['oid'] and c['conindid'] == i['indexrelid'] == relation(actual, key)['oid']
    assert relation(actual,key)['relowner'] == relation(actual,table)['relowner']
    assert relation(actual,key)['relacl'] is None and relation(actual,key)['relkind'] == 'i'
    scrub = lambda x: {k:v for k,v in x.items() if k not in ('indexrelid','indrelid','indisclustered')}
    assert scrub(i) == scrub(si) and i['indisprimary'] == (kind=='p') and i['indisunique'] and not i['indisclustered'] and si['indisclustered']
    assert strip_key(actual,key) == before, 'only the selected native key and index may be created; no rows, ACL or unrelated changes'


def check_marked(before, actual, case):
    expected = copy.deepcopy(before)
    key = case[1]
    assert index(expected,key)['indisclustered'] is False
    index(expected,key)['indisclustered'] = True
    assert actual == expected, 'marker-only operation must preserve file IDs, CTIDs, metadata, ACL and unrelated state'


def check_rewritten(before, actual, case):
    table,key,*_ = case
    expected = copy.deepcopy(before)
    # Only changing the selected physical file addresses and selected row CTIDs is permitted.
    for name in (table,key):
        old,new = relation(expected,name),relation(actual,name)
        assert new['oid'] == old['oid'] and type(new['relfilenode']) is int and new['relfilenode'] > 0 and new['relfilenode'] != old['relfilenode']
        old['relfilenode'] = new['relfilenode']
    assert rows(actual,table) == sorted(rows(before,table)) == [2,6,8]
    expected['rows'][table] = actual['rows'][table]
    assert actual == expected, 'only selected heap/index files and selected row locations may change'
    assert index(actual,key)['indisclustered']


def normalize_backup(s):
    """Compare logical/role/row equivalence across independent database identities.

    All local raw observations still compared byte-for-byte before/after Apply.
    Cross-database OIDs, file addresses and tuple locations intentionally differ.
    """
    r = copy.deepcopy(s)
    names = {x['oid']:x['relname'] for x in r['relations']}
    principals = {x['oid']:x['rolname'] for x in r['roles']}
    for row in r['relations']:
        for k in ('oid','relfilenode','reltype'): row.pop(k)
        row['relowner'] = principals[row['relowner']]
    for row in r['constraints']:
        row.pop('oid');row['conrelid']=names[row['conrelid']];row['conindid']=names[row['conindid']]
    for row in r['indexes']:
        row['indexrelid']=names[row['indexrelid']];row['indrelid']=names[row['indrelid']]
    r['schema'].pop('oid');r['schema']['nspowner']=principals[r['schema']['nspowner']]
    for row in r['roles']:row.pop('oid')
    for row in r['role_memberships']:
        for k in ('member','roleid','grantor'):row[k]=principals[row[k]]
    for t,*_ in CASES:r['rows'][t]=sorted(rows(s,t))
    # Null and duplicate sentinel values retained; location ignored only across restore.
    r['rows']['sentinel']=sorted(rows(s,'sentinel'),key=lambda v:(v is not None,v))
    return r


class Lab:
    def __init__(self,h,case,existing):
        assert case in CASES and type(existing) is bool
        self.h,self.case,self.existing=h,case,existing
        self.names=[h.LAB+'-postgresql-'+s for s in ('src','dst')]
        self.nonce=secrets.token_hex(24)
        self.ports=None

    def sql(self,node,statement,query=True):
        self.h.assert_own(node)
        return self.h.dbcmd('PostgreSql',node,'SET search_path TO pg_catalog; '+statement,query=query)

    def snapshot(self,node):return json.loads(self.sql(node,SNAPSHOT))
    def public(self,node):
        observed=json.loads(self.sql(node,PUBLIC_ORACLE))
        observed['marker']=self.sql(node,'SELECT marker FROM public.bg_review_marker;')
        return observed

    def actual_owner(self,node,statement):
        self.h.assert_own(node)
        args=['docker','exec','-i','-e','PGPASSWORD',node,'psql','-h','127.0.0.1','-U','dbcmp_writer','-d','dbcmp','-X','-v','ON_ERROR_STOP=1','-Atq']
        return self.h.cmd(args,input='SET search_path TO pg_catalog; '+statement,env={**os.environ,'PGPASSWORD':self.h.WRITE})

    def conn(self,port,owner=False):
        return self.h.connection('PostgreSql',port,'dbcmp_writer' if owner else 'dbcmp_reader',self.h.WRITE if owner else self.h.READ)

    def initialize(self,node,is_source):
        self.h.pg_fixture(node,is_source)
        self.h.check(self.sql(node,'SHOW server_version_num;')=='170012','pinned PostgreSQL 17.12')
        marker=self.nonce+(':source' if is_source else ':target')
        self.sql(node,f"""CREATE SCHEMA {SCHEMA} AUTHORIZATION dbcmp_writer;
GRANT USAGE ON SCHEMA {SCHEMA} TO dbcmp_reader;
CREATE TABLE public.bg_review_marker(marker text NOT NULL);
INSERT INTO public.bg_review_marker VALUES ('{marker}');
GRANT SELECT ON public.bg_review_marker TO dbcmp_reader,dbcmp_writer;""",False)
        values='(9),(1),(5)' if is_source else '(8),(2),(6)'
        statement=f"""CREATE TABLE {SCHEMA}.marker(value text NOT NULL);
INSERT INTO {SCHEMA}.marker VALUES ('{marker}');
CREATE TABLE {SCHEMA}.sentinel(id integer);
INSERT INTO {SCHEMA}.sentinel VALUES (11),(32),(32),(NULL);
CREATE TABLE {SCHEMA}.selected_pk(id integer NOT NULL);
CREATE TABLE {SCHEMA}.selected_unique(id integer NOT NULL);
INSERT INTO {SCHEMA}.selected_pk VALUES {values}; INSERT INTO {SCHEMA}.selected_unique VALUES {values};
GRANT SELECT ON ALL TABLES IN SCHEMA {SCHEMA} TO dbcmp_reader;
"""
        for c in CASES:
            t,k,typ,_=c
            if is_source or self.existing or c!=self.case:
                statement+=f'ALTER TABLE {SCHEMA}.{t} ADD CONSTRAINT {k} {typ}(id);'
                if is_source or c!=self.case:statement+=f'ALTER TABLE {SCHEMA}.{t} CLUSTER ON {k};'
        self.actual_owner(node,statement)
        self.h.check(self.actual_owner(node,OWNER)=='true','authenticated ordinary owner direct session')

    @contextmanager
    def restored(self):
        """Fresh independent physical PostgreSQL cluster, same local-lab database name.

        The actual target dump is restored before review. No backup connection
        or password is available from external inputs. Check exact local backup
        invariance across use, and logical equality before dispatch.
        """
        h=self.h; dst=self.names[1]; name=h.LAB+'-postgresql-restore'; before=self.snapshot(dst)
        try:
            node,_=h.launch('PostgreSql','restore'); assert node==name
            self.sql(node,f"""CREATE ROLE dbcmp_reader LOGIN PASSWORD '{h.READ}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE dbcmp_writer LOGIN PASSWORD '{h.WRITE}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION pg_catalog.pg_control_system() TO dbcmp_reader,dbcmp_writer;""",False)
            h.assert_own(dst); dump=h.cmd(['docker','exec',dst,'pg_dump','-U','postgres','--format=p','dbcmp'])
            h.assert_own(node); h.dbcmd('PostgreSql',node,dump+"\n")
            native=self.snapshot(node);pub=self.public(node)
            sysids=[self.sql(n,'SELECT system_identifier::text FROM pg_control_system();') for n in (*self.names,node)]
            h.check(len(set(sysids))==3,'actual backup restored on third distinct physical PostgreSQL cluster')
            h.check(normalize_backup(native)==normalize_backup(before),'restored backup exact observed logical catalog, ACL, roles and target values')
            h.check(pub['rows']==self.public(dst)['rows'] and pub['marker']==self.public(dst)['marker'],'restored backup independent unrelated public data and nonce')
            with h.relay_endpoint('PostgreSql',node,h.NETS[0]) as port:
                assert port not in self.ports
                yield self.conn(port),node,native,pub
                h.check(self.snapshot(node)==native and self.public(node)==pub,'restored backup local raw state and data untouched')
        finally:h.cleanup_container(name)


@contextmanager
def pair(h, case, existing):
    """One disposable source/target pair, no concurrent use by another lab."""
    before=inventory(h); lab=Lab(h,case,existing); made=False
    try:
        h.cmd(['docker','network','create','--label',h.LABEL,h.NETS[0]]);made=True
        for side,node,is_source in zip(('src','dst'),lab.names,(True,False)):
            actual,_=h.launch('PostgreSql',side);assert actual==node
            lab.initialize(node,is_source)
        with h.relay_endpoint('PostgreSql',lab.names[0],h.NETS[0]) as sp,h.relay_endpoint('PostgreSql',lab.names[1],h.NETS[0]) as tp:
            assert sp!=tp;lab.ports=(sp,tp)
            yield lab
    finally:
        for node in lab.names:h.cleanup_container(node)
        if made:
            assert h.cmd(['docker','network','inspect',h.NETS[0],'--format','{{index .Labels "bluegate.security"}}'])==h.LAB
            h.cmd(['docker','network','rm',h.NETS[0]])
        h.check(inventory(h)==before,'Docker inventory exact after pair and independent restore cleanup')
