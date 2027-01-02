import unittest
from sql_additional_direct_null_typed_native import CASES,PASS_POS,PASS_NEG,safe_driver_log,DirectLab
class H:LAB='offline'
class AdditionalDirectOracleTests(unittest.TestCase):
    def test_pinned_matrix(self):
        self.assertEqual(len(CASES),19)
        self.assertEqual(sum(not c.reject and c.required for c in CASES),9)
        self.assertEqual(sum(not c.reject and not c.required for c in CASES),9)
        self.assertEqual(sum(c.reject for c in CASES),1)
        self.assertEqual(len(PASS_POS),6);self.assertEqual(len(PASS_NEG),3)
    def test_redacted_driver(self):
        result=safe_driver_log('\n'.join(PASS_POS),'credential secret')
        self.assertTrue(all(x in result for x in PASS_POS));self.assertNotIn('secret',result)
        self.assertIn('additional_direct_blocked:additional_direct_stale',safe_driver_log('additional_direct_blocked:additional_direct_stale',''))
    def test_complete_unfiltered_history(self):
        c=next(x for x in CASES if x.name=='bg_adn_nvmax_tight');lab=DirectLab(H())
        self.assertGreater(len(c.full1),8000)
        q=lab.chunk_query(c,-7,len(c.full1));self.assertIn('CONVERT(varbinary(max),t.n)',q);self.assertNotIn(' WHERE ',q)
if __name__=='__main__':unittest.main()
