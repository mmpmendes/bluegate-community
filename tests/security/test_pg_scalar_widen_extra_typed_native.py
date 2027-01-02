import unittest
from pg_scalar_widen_extra_typed_native import EXTRA_CASES, EXPECTED_REWRITE, ExtraWidenLab, independent_trial

class TrialLab:
    def __init__(self,lines):self.lines=lines;self.calls=[]
    def qname(self,name):return 'bg_id_scope.'+name
    def batch(self,sql):return sql+'\n'
    def widen(self,c):return self.batch('ALTER TABLE '+self.qname(c.name)+' ALTER COLUMN payload TYPE '+c.new_type+';')
    def query_rows(self,c,desired):return 'SELECT native_exact_rows;'
    def tx(self,node,sql,outcome):
        self.calls.append((node,sql,outcome));return self.lines

class ExtraWidenTrialTests(unittest.TestCase):
    def test_exact_new_cases_only(self):
        self.assertEqual([(c.name,c.old_type,c.new_type) for c in EXTRA_CASES],[
            ('bg_col_widen_numeric_precision','numeric(10,2)','numeric(14,2)'),
            ('bg_col_widen_small_big','smallint','bigint')])
        self.assertEqual(EXPECTED_REWRITE,{EXTRA_CASES[0].name:False,EXTRA_CASES[1].name:True})
        self.assertTrue(all(c.with_id and c.nullable for c in EXTRA_CASES))

    def test_actual_file_observation_in_rollback_trial_not_inferred(self):
        for c,after in ((EXTRA_CASES[0],'42'),(EXTRA_CASES[1],'43')):
            lab=TrialLab('42\n'+after+'\n1:VAB\n1:VAB\n9:N')
            result=independent_trial(lab,'owned',c,3,('1:VAB','1:VAB','9:N'),('identity','42'))
            self.assertEqual(result['actualStorageIdentifierChanged'],after!='42')
            self.assertEqual(result['expectedClosedWriterRewrite'],EXPECTED_REWRITE[c.name])
            node,sql,outcome=lab.calls[0];self.assertEqual((node,outcome),('owned','ROLLBACK'))
            self.assertEqual(sql.count('pg_relation_filenode'),2)
            self.assertIn('TYPE '+c.new_type,sql)
        # Contrary actual outcome is returned as contrary evidence; the run
        # requires exact policy match before dispatching the product writer.
        result=independent_trial(TrialLab('42\n99\n1:VAB'), 'owned',EXTRA_CASES[0],1,('1:VAB',),('identity','42'))
        self.assertTrue(result['actualStorageIdentifierChanged'])
        self.assertFalse(result['expectedClosedWriterRewrite'])

    def test_malformed_or_wrong_native_rows_rejected(self):
        for bad in ('bad\n42\n1:VAB','42\n42\n1:V00','42\n42','99\n99\n1:VAB'):
            with self.assertRaises(AssertionError):
                independent_trial(TrialLab(bad),'owned',EXTRA_CASES[0],1,('1:VAB',),('identity','42'))

if __name__=='__main__':unittest.main()
