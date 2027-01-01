import re
import unittest
from native_snapshot_batch import BatchPlanChanged,Query,SnapshotPlan,marker,frame,parse,readonly,read_batch,capture_sequential,replay,prove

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
if __name__=='__main__':unittest.main()
