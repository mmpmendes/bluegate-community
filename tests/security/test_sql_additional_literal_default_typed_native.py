import hashlib,unittest
from sql_additional_literal_default_typed_native import CASES,FAMILIES,AdditionalDefaultLab,decode_chunks,chunks_for_seed,certificate,CERT
class H:LAB='offline'
class AdditionalDefaultOracleTests(unittest.TestCase):
    def test_exact_pinned_matrix(self):
        self.assertEqual(len(CASES),21)
        self.assertEqual(len({c.name for c in CASES}),21)
        self.assertEqual(sum(c.reject for c in CASES),3)
        self.assertEqual(sum(c.required and not c.reject for c in CASES),9)
        self.assertEqual(sum(not c.required and not c.reject for c in CASES),9)
        self.assertEqual(next(c for c in CASES if c.name=='bg_ad_money_req').literal,'-922337203685477.5808')
        self.assertEqual(next(c for c in CASES if c.name=='bg_ad_vmax_req').literal,"'ASCII '') '")
    def test_max_complete_native_lengths_and_chunks(self):
        for c in CASES:
            if c.full1 is None:continue
            for raw in (c.full1,c.full2):
                self.assertGreater(len(raw),8000)
                lines=[str(i+1)+'|'+raw[i:i+100].hex().upper() for i in range(0,len(raw),100)]
                self.assertEqual(decode_chunks(lines,len(raw)),raw)
                self.assertEqual(certificate(raw),'V'+str(len(raw))+':'+hashlib.sha256(raw).hexdigest().upper())
                self.assertTrue(CERT.fullmatch(certificate(raw)))
                for bad in (lines[:-1],lines[1:],lines+[lines[-1]]):
                    with self.assertRaises(AssertionError):decode_chunks(bad,len(raw))
    def test_full_bytes_not_prefix(self):
        lab=AdditionalDefaultLab(H())
        c=next(c for c in CASES if c.name=='bg_ad_nvmax_req')
        q=lab.chunk_query(c,91,len(c.full1))
        self.assertIn('CONVERT(varbinary(max),t.n)',q)
        self.assertIn('SUBSTRING',q)
        self.assertIn('(9001)',q)
        self.assertNotIn('varbinary(8000)',q)
        self.assertNotIn(' WHERE ',q)
        self.assertEqual(chunks_for_seed(['91|1|00FF','92|1|N','91|101|AA'],91),['1|00FF','101|AA'])
        with self.assertRaises(AssertionError):chunks_for_seed(['91|1|N'],91)
        self.assertIn('HASHBYTES',lab.cert_expr('n'))
        self.assertIn('DATALENGTH',lab.cert_expr('n'))
if __name__=='__main__':unittest.main()
