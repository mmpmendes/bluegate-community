import unittest
from sql_additional_direct_null_typed_native import CASES,PASS_POS,PASS_NEG,safe_driver_log,DirectLab,requires_overflow,direct_identity_effect,all_direct_identities,direct_physical_effect
class H:LAB='offline'
class AdditionalDirectOracleTests(unittest.TestCase):
    def test_pinned_matrix(self):
        self.assertEqual(len(CASES),19)
        self.assertEqual(sum(not c.reject and c.required for c in CASES),9)
        self.assertEqual(sum(not c.reject and not c.required for c in CASES),9)
        self.assertEqual(sum(c.reject for c in CASES),1)
        self.assertEqual(len(PASS_POS),6);self.assertEqual(len(PASS_NEG),3)
    def test_direct_max_tighten_only_narrow_native_allocation(self):
        c=next(x for x in CASES if x.name=='bg_adn_vmax_tight')
        relax=next(x for x in CASES if x.name=='bg_adn_vmax_relax')
        finite=next(x for x in CASES if x.name=='bg_adn_real_tight')
        self.assertEqual(sum(requires_overflow(x) for x in CASES),3)
        before='0 1 101 102 0\n201 1 102 1\n202 2 101 1'
        after=before+'\n203 3 102 1'
        self.assertTrue(direct_identity_effect(c,before,after))
        self.assertFalse(direct_identity_effect(c,before,before))
        for x in (relax,finite):
            self.assertTrue(direct_identity_effect(x,before,before))
            self.assertFalse(direct_identity_effect(x,before,after))
        for bad in (after.replace('202 2','204 2'),after.replace('203 3 102 1','203 3 101 1'),
                    after.replace('203 3 102 1','203 3 102 2'),after+'\n204 3 102 1',after.replace('203 3','202 3')):
            self.assertFalse(direct_identity_effect(c,before,bad))
        self.assertTrue(all_direct_identities(c,[(c.name,before),('other','old')],[(c.name,after),('other','old')]))
        self.assertFalse(all_direct_identities(c,[(c.name,before),('other','old')],[(c.name,after),('other','changed')]))
    def test_physical_prefix_and_allocation_suffix_are_both_exact(self):
        c=next(x for x in CASES if x.name=='bg_adn_vmax_tight');relax=next(x for x in CASES if x.name=='bg_adn_vmax_relax')
        old='0 1 101 102 0\n201 1 102 1\n202 2 101 1';new=old+'\n203 3 102 1'
        prefix='202 2027-01-01T00:00:00 1 NULL\n0 101 102'
        a=prefix+'\n'+old.split('\n',1)[1];b=prefix+'\n'+new.split('\n',1)[1]
        self.assertTrue(direct_physical_effect(c,a,b,old,new))
        self.assertFalse(direct_physical_effect(c,a,a,old,new));self.assertFalse(direct_physical_effect(c,a,b.replace('202 2027','999 2027'),old,new))
        self.assertFalse(direct_physical_effect(c,a,b.replace('203 3','204 3'),old,new))
        self.assertFalse(direct_physical_effect(c,a,b,old,new.replace('203 3','204 3')))
        self.assertTrue(direct_physical_effect(relax,a,a,old,old));self.assertFalse(direct_physical_effect(relax,a,b,old,new))
    def test_redacted_driver(self):
        result=safe_driver_log('\n'.join(PASS_POS),'credential secret')
        self.assertTrue(all(x in result for x in PASS_POS));self.assertNotIn('secret',result)
        self.assertIn('additional_direct_blocked:additional_direct_stale',safe_driver_log('additional_direct_blocked:additional_direct_stale',''))
    def test_complete_unfiltered_history(self):
        c=next(x for x in CASES if x.name=='bg_adn_nvmax_tight');lab=DirectLab(H())
        self.assertGreater(len(c.full1),8000)
        q=lab.chunk_query(c,-7,len(c.full1));self.assertIn('CONVERT(varbinary(max),t.n)',q);self.assertNotIn(' WHERE ',q)
if __name__=='__main__':unittest.main()
