import re
import unittest
from native_snapshot_batch import BatchPlanChanged,Query,SnapshotPlan,marker,frame,parse,readonly,read_batch,capture_sequential,replay,prove,SnapshotBatcher

TOKEN='0123456789abcdef01234567'
Q=SnapshotPlan((Query('owned','dbcmp','SELECT 1;'),Query('owned','dbcmp','SELECT 2;'),Query('owned','dbcmp',"SELECT 'é';")))
VALUES=('0\nNULL\n0','', 'a\u2028b\n  é  \nnext')
def output(values):
    return '\n'.join(x for i,value in enumerate(values) for x in (marker(TOKEN,i,'BEGIN'),value,marker(TOKEN,i,'END')))

class FakeLab:
    engine='SqlServer'
    def __init__(self):self.calls=[];self.answers={('dbcmp','SELECT 1;'):'a\n\n b',('master','SELECT 2;'):'',('dbcmp','SELECT 3;'):'V00\nV00\nN'}
    def admin(self,node,statement,query=True,db='dbcmp'):
        self.calls.append((node,db,statement))
        if 'BG_SNAP_' not in statement:return self.answers[(db,statement)]
        markers=re.findall(r"SELECT N'(BG_SNAP_[a-f0-9_]+(?:BEGIN|END))';",statement)
        assert markers
        sqls=re.findall(r'(?m)^SELECT \d+;',statement)
        return '\n'.join(v for i,q in enumerate(sqls) for v in (markers[2*i],self.answers[(db,q)],markers[2*i+1]))

class BatchTests(unittest.TestCase):
    def test_readonly_fixed_query_classes(self):
        for sql in ('SELECT x FROM t;','SELECT count(*) FROM t; SELECT 1;',
          "SET TIME ZONE 'UTC'; SELECT pg_catalog.encode(x,'hex');",
          "DECLARE @id int=OBJECT_ID(N'dbo.t'); IF @id IS NULL THROW 51000,N'fixture table absent',1; SELECT @id;",
          "SELECT 'DROP TABLE' AS text;","WITH c AS (SELECT 1 AS n) SELECT n FROM c;"):
            self.assertTrue(readonly(sql),sql)
        for sql in ('DROP TABLE t;','SELECT * INTO new_t FROM t;','SELECT nextval(\'seq\');','SELECT 1; INSERT INTO t VALUES(1);','SET ROLE db_owner; SELECT 1;','BEGIN; SELECT 1; COMMIT;'):
            self.assertFalse(readonly(sql),sql)
    def test_marker_byte_equivalence(self):
        self.assertEqual(parse(output(VALUES),Q,TOKEN),VALUES)
        self.assertIn('BEGIN READ ONLY',frame('PostgreSql',Q,TOKEN))
        self.assertIn('GO',frame('SqlServer',Q,TOKEN))
    def test_delimiter_fail_closed(self):
        base=output(VALUES)
        for bad in (base+'\nextra',base.replace(marker(TOKEN,1,'END'),'missing'),base.replace(marker(TOKEN,1,'BEGIN'),marker(TOKEN,0,'BEGIN')),base.replace(marker(TOKEN,1,'BEGIN'),marker(TOKEN,1,'END')),base.split(marker(TOKEN,2,'END'))[0]):
            with self.assertRaises(BatchPlanChanged):parse(bad,Q,TOKEN)
    def test_two_databases_one_endpoint_exact_oracle_replay(self):
        lab=FakeLab()
        def callback():return (lab.admin('owned','SELECT 1;'),(lab.admin('owned','SELECT 2;',db='master'),lab.admin('owned','SELECT 3;')))
        plan,proof=prove(lab,callback)
        self.assertTrue(proof['byteAndOracleEqual'])
        self.assertEqual(proof['sequentialCalls'],3)
        self.assertEqual(proof['batchedCalls'],2)
        self.assertEqual(len(lab.calls),5)
        self.assertEqual(replay(lab,callback,plan,read_batch(lab,plan,TOKEN)),('a\n\n b',('','V00\nV00\nN')))
    def test_replay_changed_query_fails_and_restores_original(self):
        lab=FakeLab();plan,values,_=capture_sequential(lab,lambda:lab.admin('owned','SELECT 1;'))
        with self.assertRaises(BatchPlanChanged):replay(lab,lambda:lab.admin('owned','SELECT 3;'),plan,values)
        self.assertEqual(lab.admin('owned','SELECT 3;'),'V00\nV00\nN')
        with self.assertRaises(BatchPlanChanged):replay(lab,lambda:None,plan,values)
        with self.assertRaises(AssertionError):SnapshotPlan((Query('a','dbcmp','SELECT 1;'),Query('b','dbcmp','SELECT 1;')))

class SnapshotAccelerationTests(unittest.TestCase):
    def test_fresh_result_each_call_proof_then_batch(self):
        lab=FakeLab();callback=lambda node,names:(lab.admin(node,'SELECT 1;'),lab.admin(node,'SELECT 3;'))
        b=SnapshotBatcher(lab,callback)
        self.assertEqual(b('owned',('t',)),('a\n\n b','V00\nV00\nN'))
        self.assertEqual(len(lab.calls),3) # two sequential, one batch
        # Fresh changed bytes are read; results are never memoized.
        lab.answers[('dbcmp','SELECT 3;')]='V01\nV01\nN'
        for _ in range(4):self.assertEqual(b('owned',('t',))[1],'V01\nV01\nN')
        self.assertEqual(len(lab.calls),7)
        r=b.receipt();self.assertEqual(r['proofs'],1);self.assertEqual(r['replays'],4)
        self.assertEqual(r['exactSequentialEquivalentCalls'],10);self.assertEqual(r['actualAdminCalls'],7)
        self.assertEqual(r['observedSavedAdminCalls'],3)
        self.assertTrue(r['proofReceipts'][0]['byteAndOracleEqual'])
    def test_changed_dynamic_select_shape_reproves_once(self):
        lab=FakeLab()
        def callback(node,names):
            shape=lab.admin(node,'SELECT 1;')
            return shape,lab.admin(node,'SELECT 2;' if shape=='two' else 'SELECT 3;',db='master' if shape=='two' else 'dbcmp')
        b=SnapshotBatcher(lab,callback)
        self.assertEqual(b('owned',('t',))[1],'V00\nV00\nN')
        lab.answers[('dbcmp','SELECT 1;')]='two'
        self.assertEqual(b('owned',('t',)),('two',''))
        self.assertEqual(b('owned',('t',)),('two',''))
        r=b.receipt();self.assertEqual(r['proofs'],2);self.assertEqual(r['shapeChanges'],1);self.assertEqual(r['replays'],1)
        self.assertEqual(r['fallbacks'],0)
    def test_mismatched_batch_never_used_and_exact_fallback(self):
        class BadLab(FakeLab):
            def admin(self,node,statement,query=True,db='dbcmp'):
                raw=super().admin(node,statement,query,db)
                # Wrong byte only in framed output.
                return raw.replace('V00','VFF') if 'BG_SNAP_' in statement else raw
        lab=BadLab();b=SnapshotBatcher(lab,lambda node,names:lab.admin(node,'SELECT 3;'))
        self.assertEqual(b('owned',('t',)),'V00\nV00\nN')
        lab.answers[('dbcmp','SELECT 3;')]='V01'
        self.assertEqual(b('owned',('t',)),'V01')
        r=b.receipt();self.assertEqual(r['proofs'],0);self.assertEqual(r['fallbacks'],2);self.assertEqual(r['batchedAdminCalls'],1)
        self.assertEqual(r['disabledKeys'],1)
    def test_key_isolated_per_endpoint_and_shape(self):
        lab=FakeLab();b=SnapshotBatcher(lab,lambda node,names:lab.admin(node,'SELECT 1;'))
        for endpoint,names in (('source',('a',)),('target',('a',)),('target',('a','b')),('source',('a',))):
            self.assertEqual(b(endpoint,names),'a\n\n b')
        r=b.receipt();self.assertEqual(r['proofs'],3);self.assertEqual(r['replays'],1)
        self.assertEqual(r['actualAdminCalls'],7)
    def test_unsupported_read_shape_uses_original_only(self):
        lab=FakeLab();lab.answers[('dbcmp','SHOW search_path;')]='pg_catalog'
        b=SnapshotBatcher(lab,lambda node,names:lab.admin(node,'SHOW search_path;'))
        self.assertEqual(b('owned',('t',)),'pg_catalog')
        self.assertEqual(b('owned',('t',)),'pg_catalog')
        r=b.receipt();self.assertEqual(r['unsupportedPlans'],1);self.assertEqual(r['batchedAdminCalls'],0)

if __name__=='__main__':unittest.main()
