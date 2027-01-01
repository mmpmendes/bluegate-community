"""Offline-only fixture and query-shape checks; no Docker or DB."""
from pathlib import Path
import unittest
import pg_global_default_projection_ordinary as gate

class FakeHarness:
    LAB='bluegate-sec-synthetic';LABEL='bluegate.security='+LAB
    NETS=[LAB+'-net'];PG_IMAGE='synthetic';PASSWORD='synthetic';DOTNET=Path('/synthetic/dotnet')
    def __init__(self):self.actions=[];self.N=0;self.port=11000
    def freeport(self):self.port+=1;return self.port
    def assert_own(self,name):assert name in [self.LAB+'-postgresql-src',self.LAB+'-postgresql-dst']
    def cleanup_container(self,name):self.assert_own(name);self.actions.append(('cleanup',name))
    def waitfor(self,fn):return fn()
    def check(self,ok,message):
        if not ok:raise AssertionError(message)
        self.N+=1
    def cmd(self,args,**kwargs):
        self.actions.append(tuple(args))
        if args[:3]==['docker','network','inspect']:return self.LAB
        if str(args[0])==str(self.DOTNET):return '\n'.join([
            'PASS global native: same-row DEFAULT projections match normal catalog on both endpoints',
            'PASS global native: opaque and unselected DEFAULTs retained',
            'PASS global native: observations bind physical identity and catalog fingerprints',
            'PASS global native: raw projection accessible while original relation lock held',
            'PASS global native: complete two raw DEFAULT projections match prior snapshot under original lock',
            'PASS global native: actual normal catalog query journal matches in independent read-only snapshot under original lock',
            'DIAGNOSTIC deparsed=timeout;global=timeout;literal=timeout;unlocked=completed'])
        return ''
    def dbcmd(self,engine,node,statement,query=False):
        self.assert_own(node);self.actions.append(('sql',node,statement))
        if statement=='SELECT 1;':return '1'
        if statement=='SHOW server_version_num;':return '170012'
        if statement==gate.WITNESS:return 'stable-'+node
        if statement.startswith(gate.FIXTURE):return ''
        raise AssertionError('unexpected fixture statement')

class OfflineTest(unittest.TestCase):
    def test_coordinator_no_privilege_or_apply_and_exact_count(self):
        h=FakeHarness();gate.run(h);self.assertEqual(h.N,12)
        self.assertEqual(len([a for a in h.actions if a[0]=='cleanup']),2)
        sql=[a[2].upper() for a in h.actions if a[0]=='sql']
        self.assertTrue(all(not any(x in s for x in ('CREATE ROLE','CREATE USER','GRANT ','REVOKE ','ALTER ROLE','ALTER USER')) for s in sql))
        self.assertFalse(any('Apply' in str(a) for a in h.actions))
    def test_copied_query_is_exact_adapter_projection_with_same_tuple_appended(self):
        root=gate.ROOT
        adapter=(root/'src/DbCompare.PostgreSql/PostgreSqlAdapter.cs').read_text()
        collector=(root/'src/DbCompare.PostgreSql/PostgreSqlGlobalDefaultProjectionReadOnly.cs').read_text()
        def adapter_sql(prefix):
            a=adapter.index(prefix);b=adapter.index('\n""",r=>',a);return adapter[a:b]
        def native_sql(name):
            prefix=f'internal const string {name}="""\n';a=collector.index(prefix)+len(prefix);b=collector.index('\n""";',a);return collector[a:b]
        first=adapter_sql('SELECT a.attrelid::bigint,a.attnum::int,a.attname,')
        second=adapter_sql('SELECT ad.adrelid::bigint,ad.adnum::int,pg_get_expr')
        self.assertEqual(native_sql('GlobalSql'),first.replace('\nFROM pg_attribute a JOIN pg_class c',',n.nspname,c.relname,ad.adbin::text\nFROM pg_attribute a JOIN pg_class c',1))
        self.assertEqual(native_sql('LiteralSql'),second.replace('\nFROM pg_attrdef ad JOIN pg_class t',',ad.oid::bigint,ad.adbin::text\nFROM pg_attrdef ad JOIN pg_class t',1))
    def test_selectors_are_exclusive(self):
        with self.assertRaises(RuntimeError):gate.admit({})
        with self.assertRaises(RuntimeError):gate.admit({'BLUEGATE_LAB_TERMS_ACCEPTED':'1',gate.SELECTOR:'1','BLUEGATE_OTHER_ONLY':'1'})

if __name__=='__main__':unittest.main()
