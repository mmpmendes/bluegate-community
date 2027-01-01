import unittest
from sql_multi_default_append_normal_web import expected_sql,expected_display,effects,bound_body,EFFECT,ROWS,CELLS,HISTORY
from sql_multi_default_append_typed_native import CASES

class MultiDefaultWebTests(unittest.TestCase):
    def test_mixed_prefix_and_literal_exact(self):
        sql=expected_sql(CASES[0])
        self.assertIn("DEFAULT (N'Å漢 ')",sql)
        self.assertIn('DEFAULT (-9223372036854775808)',sql)
        self.assertNotIn('tail_later',sql)
        self.assertNotIn('WITH VALUES',sql)
        self.assertTrue(expected_display(CASES[0]).endswith(sql+'\n'))
    def test_effects(self):
        mixed=effects(CASES[0])
        self.assertEqual([e['historicalNull'] for e in mixed],[True,False,False,True])
        self.assertEqual(mixed[0]['futureDefaultSql'],'(-7)')
        self.assertEqual(mixed[0]['historicalValueSql'],'NULL')
        self.assertEqual(mixed[-1]['futureDefaultSql'],None)
        self.assertEqual(effects(CASES[1])[0]['futureDefaultSql'],'(0x00FF)')
        self.assertTrue(all(e['historicalNull'] for e in effects(CASES[1])))
        self.assertEqual(CASES[2].required_cells,9)
    def test_exact_confirmation(self):
        for history in (True,False):
            r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c','ddl':{EFFECT:'f'*64,ROWS:3,CELLS:6 if history else 0,HISTORY:history}}
            b=bound_body(r,'writer')
            self.assertEqual(b[EFFECT],'f'*64)
            self.assertEqual(b[ROWS],3)
            self.assertEqual(b[CELLS],6 if history else 0)
            self.assertEqual(b['existingRowsConfirmed'],history)
            self.assertIsNone(bound_body(r,'writer',**{EFFECT:None})[EFFECT])
if __name__=='__main__':unittest.main()
