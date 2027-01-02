import unittest
from sql_additional_existing_default_fill_typed_native import CASES,NO_NULL,null_count,filled_rows,decode_duplicate_chunks,certificate,PASS_POS,PASS_NEG,safe_driver_log,FillLab,native_fill_identity_effect,all_native_fill_identities
class H:LAB='offline'
class AdditionalFillOracleTests(unittest.TestCase):
    def test_manifest_and_exact_null_counts(self):
        self.assertEqual(len(CASES),13)
        self.assertEqual(sum(c.reject for c in CASES),4)
        self.assertEqual(sum(not c.reject for c in CASES),9)
        self.assertTrue(all(null_count(c)==(0 if c.name==NO_NULL else 2) for c in CASES))
        self.assertEqual(len(PASS_POS),7);self.assertEqual(len(PASS_NEG),3)
    def test_only_exact_nulls_replaced(self):
        a=certificate(b'a');b=certificate(b'b');d=certificate(b'default')
        old=f'-7|N\n-7|N\n9|{a}\n9|{a}\n10|{b}'
        result=filled_rows(old,d)
        self.assertEqual(result,tuple(sorted((f'-7|{d}',f'-7|{d}',f'9|{a}',f'9|{a}',f'10|{b}'))))
        self.assertEqual(result.count(f'9|{a}'),2)
    def test_every_duplicate_max_chunk_checked(self):
        c=next(c for c in CASES if c.name=='bg_af_nvmax')
        value=c.full1;self.assertGreater(len(value),8000)
        lines=[x for i in range(0,len(value),100) for x in [str(i+1)+'|'+value[i:i+100].hex()]*2]
        self.assertEqual(decode_duplicate_chunks(lines,len(value),2),value)
        wrong=lines.copy();wrong[1]=wrong[1][:-2]+'FF'
        with self.assertRaises(AssertionError):decode_duplicate_chunks(wrong,len(value),2)
        with self.assertRaises(AssertionError):decode_duplicate_chunks(lines[:-2],len(value),2)
        lab=FillLab(H());self.assertIn('varbinary(max)',lab.chunk_query(c,9,len(value)))
    def test_exact_native_max_only_overflow_addition(self):
        c=next(c for c in CASES if c.name=='bg_af_vmax')
        finite=next(c for c in CASES if c.name=='bg_af_real')
        before='DEFAULT exact association with spaces\n0 1 101 102 0\n201 1 102 1\n202 2 101 1'
        after=before+'\n203 3 102 1'
        self.assertTrue(native_fill_identity_effect(c,before,after))
        self.assertFalse(native_fill_identity_effect(c,before,before))
        self.assertTrue(native_fill_identity_effect(finite,before,before))
        self.assertFalse(native_fill_identity_effect(finite,before,after))
        for bad in (after.replace('DEFAULT exact','DEFAULT changed'),after.replace('202 2','204 2'),
                    after.replace('203 3 102 1','203 3 101 1'),after.replace('203 3 102 1','203 3 102 2'),
                    after+'\n204 3 102 1',after.replace('203 3','202 3')):
            self.assertFalse(native_fill_identity_effect(c,before,bad))
        self.assertTrue(all_native_fill_identities(c,[(c.name,before),('other','old')],[(c.name,after),('other','old')]))
        self.assertFalse(all_native_fill_identities(c,[(c.name,before),('other','old')],[(c.name,after),('other','changed')]))
    def test_bounded_driver_log(self):
        s=safe_driver_log('\n'.join(PASS_POS),'SECRET-CREDENTIAL')
        self.assertTrue(all(x in s for x in PASS_POS))
        self.assertNotIn('SECRET-CREDENTIAL',s)
        self.assertIn('UNRECOGNIZED_OUTPUT_SHA256',s)
        self.assertIn('additional_fill_blocked:additional_fill_consent',safe_driver_log('additional_fill_blocked:additional_fill_consent',''))
if __name__=='__main__':unittest.main()
