"""Offline-only checks for the exact closed native fixture."""
import unittest
from unittest.mock import Mock, patch
from sql_additional_required_empty_native import RequiredLab, CASES, ONE, FINITE, MAX
from sql_additional_required_empty_normal_web import exercise, expected_artifact

class H:
    LAB='offline'
class RequiredAdditionalTests(unittest.TestCase):
    def test_exact_family_and_fixture_manifest(self):
        self.assertEqual(len(CASES),5)
        self.assertEqual(len(FINITE),6)
        self.assertEqual(len(MAX),3)
        self.assertEqual(ONE,FINITE[:1])
        self.assertEqual([x.negative for x in CASES],['','','','nonempty','late'])
        self.assertEqual([x.passed for x in CASES],[9,9,9,4,5])
        self.assertEqual({name for name,_,_ in (*FINITE,*MAX)},{'tail_real','tail_float','tail_money','tail_smallmoney','tail_datetime','tail_smalldatetime','tail_vmax','tail_nvmax','tail_bmax'})
        for name,typ,value in MAX:
            self.assertIn('(max)',typ)
            self.assertIn('REPLICATE',value)
    def test_independent_allocation_inventory_exact(self):
        lab=RequiredLab(H())
        initial=lab.parse_allocations('0 1 13 14 100 1 14 1')
        max_after=lab.parse_allocations('0 1 13 14 100 1 14 1\n0 1 13 14 101 2 13 1')
        self.assertTrue(lab.allocations_exact(initial,initial,CASES[0]))
        self.assertFalse(lab.allocations_exact(initial,max_after,CASES[1]))
        self.assertTrue(lab.allocations_exact(initial,max_after,CASES[2]))
        self.assertFalse(lab.allocations_exact(initial,initial,CASES[2]))
        self.assertFalse(lab.allocations_exact(initial,((0,1,13,14,99,1,14,1),max_after[1]),CASES[2]))
        self.assertFalse(lab.allocations_exact(initial,(initial[0],(0,1,13,14,101,2,14,1)),CASES[2]))
        for bad in ('','0 1 13 14 100 7 14 1','0 1 13 14 100 1 13 1','0 1 13 14 100 1 14 1\n0 1 13 14 100 2 13 1'):
            with self.assertRaises(AssertionError):lab.parse_allocations(bad)
    def test_exact_max_probe_native_hash_length_no_truncation(self):
        lab=RequiredLab(H());lab.tx=Mock(return_value='f'*64);lab.admin=Mock(return_value='f'*64)
        self.assertEqual(lab.future_witness('src',CASES[2]),'f'*64)
        self.assertEqual(lab.future_witness('dst',CASES[2],True),'f'*64)
        node,sql,outcome=lab.tx.call_args.args
        self.assertEqual((node,outcome),('dst','ROLLBACK'))
        for name,_,value in MAX:
            self.assertIn('DATALENGTH(['+name+'])',sql)
            self.assertIn('CONVERT(varbinary(max),['+name+'])',sql)
            self.assertIn(value,sql)
        self.assertIn("HASHBYTES('SHA2_256'",sql)

    def test_closed_web_matrix_refuses_complete_and_partial(self):
        c=CASES[2]
        lab=Mock(names=['src','dst'])
        lab.h.N=0
        lab.state_columns.return_value=('graph',)
        lab.allocation.return_value=('allocation',)
        api=Mock();results=[];failures=[]
        rows={name:{'state':'SourceOnly','differenceId':name} for name,_,_ in c.columns}
        with patch('sql_additional_required_empty_normal_web.selected_rows',return_value=rows),patch('sql_additional_required_empty_normal_web.refused') as refused,patch('sql_additional_required_empty_normal_web.closed_review') as closed:
            exercise(api,lab,[c],[c.name],'writer',('graph',),('graph',),'restore',results,failures)
            self.assertEqual(refused.call_count,2)
            self.assertEqual(closed.call_args.args[3],list(reversed(list(rows))))
            self.assertIn('Application-only review',expected_artifact(c))
            self.assertIn('[tail_bmax] varbinary(max) NOT NULL;',expected_artifact(c))
            self.assertNotIn(' DEFAULT',expected_artifact(c))
        self.assertEqual(results[0]['state'],'closed')
        self.assertEqual(failures,[])
        api.req.assert_not_called()

if __name__=='__main__':unittest.main()
