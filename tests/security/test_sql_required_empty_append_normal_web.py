"""Offline exact contract tests; no Docker or DB access."""
import unittest
from unittest.mock import Mock
from sql_required_empty_append_normal_web import CASES,expected_sql,exact_artifact,exact_command,independent_insert,outcome_diagnostic,LATE_CODE

class FixtureTests(unittest.TestCase):
    def test_exact_grouped_suffix(self):
        one,many,*_=CASES
        self.assertEqual(expected_sql(one),'ALTER TABLE [dbo].[bg_req_empty_one] ADD [tail_int] int NOT NULL;')
        sql=expected_sql(many)
        self.assertIn('[tail_unicode] nvarchar(17) COLLATE Latin1_General_100_CI_AS_SC NOT NULL, [tail_bytes] varbinary(12) NOT NULL',sql)
        self.assertTrue(sql.endswith('[tail_bit] bit NOT NULL;'))
        self.assertTrue(exact_command(sql,many))
        for bad in (sql.replace('NOT NULL','NULL',1),sql+' DELETE FROM dbo.bg_req_empty_many;',sql.replace('17','18',1),sql.replace('[tail_unicode]','[tail_wrong]',1)):
            self.assertFalse(exact_command(bad,many))
    def test_guarded_artifact_exact(self):
        c=CASES[0]
        script="-- Application-only required empty append review\nIF DB_NAME()<>N'dbcmp' THROW 50000, 'Review target database', 1;\nTHROW 50000, 'Application-only review; use Bluegate after native admission', 1;\n"+expected_sql(c)
        self.assertTrue(exact_artifact(script,c))
        for bad in (expected_sql(c),script.replace("N'dbcmp'","N'other'"),script+'\nDROP TABLE dbo.bg_req_empty_one;'):
            self.assertFalse(exact_artifact(bad,c))
    def test_explicit_binary_oracle_rolls_back(self):
        lab=Mock(names=['source','target']);lab.qname.return_value='dbo.bg_req_empty_many';lab.batch.side_effect=lambda s:s
        lab.tx.return_value='V00:V01'
        self.assertEqual(independent_insert(lab,CASES[1]),('V00:V01',))
        node,sql,outcome=lab.tx.call_args.args
        self.assertEqual((node,outcome),('target','ROLLBACK'))
        self.assertIn("VALUES(99,8,N'Ω ',0x00FF,-123.4567",sql)
        self.assertIn('CONVERT(varbinary(max),tail_offset)',sql)
    def test_terminal_diagnostics_and_late_exact(self):
        self.assertEqual(LATE_CODE,'stale_plan')
        self.assertEqual(outcome_diagnostic({'state':'rejected','code':LATE_CODE,'changes':0}),{'state':'rejected','code':'stale_plan','changes':0})
        self.assertEqual(outcome_diagnostic({'state':'sensitive text','code':'secret=private','changes':'1'}),{'state':None,'code':None,'changes':None})
if __name__=='__main__':unittest.main()
