import unittest
from sql_typed_default_normal_web import expected_sql,expected_display,bound_body,EFFECT,ROWS,literal,exact_review_diagnostic
from sql_typed_default_native import CASES
class TypedDefaultWebTests(unittest.TestCase):
    def test_required_literal_bytes(self):
        c=next(c for c in CASES if c.name=='bg_td_nv_req')
        self.assertIn("DEFAULT (N'Å漢𝄞 ')",expected_sql(c))
        self.assertIn('NOT NULL',expected_sql(c));self.assertNotIn('WITH VALUES',expected_sql(c))
        self.assertTrue(expected_display(c).endswith(expected_sql(c)+'\n'))
    def test_required_only_echo(self):
        c=CASES[0];r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c','ddl':{EFFECT:'f'*64,ROWS:3}}
        b=bound_body(r,'writer',c);self.assertTrue(b['existingRowsConfirmed']);self.assertEqual(b[ROWS],3)
        c=next(c for c in CASES if not c.required)
        b=bound_body(r,'writer',c);self.assertFalse(b['existingRowsConfirmed']);self.assertNotIn(EFFECT,b);self.assertNotIn(ROWS,b)
    def test_fixed_review_diagnostic_does_not_expose_sql_or_reason(self):
        c=CASES[0]
        d=exact_review_diagnostic({'eligible':False,'destructive':False,'reason':'credential-secret','ddl':{'sql':'credential-secret'}},c)
        self.assertEqual(d['reasonClass'],'other_blocked');self.assertFalse(d['sqlExact']);self.assertNotIn('credential-secret',str(d))
        good=exact_review_diagnostic({'eligible':True,'destructive':False,'ddl':{'sql':expected_sql(c)}},c)
        self.assertTrue(good['eligible'] and good['sqlExact']);self.assertEqual(good['reasonClass'],'none')
    def test_signed_decimal_and_binary(self):
        self.assertEqual(literal(next(c for c in CASES if c.name=='bg_td_dec_null')),'(-0.0001)')
        self.assertEqual(literal(next(c for c in CASES if c.name=='bg_td_bin_req')),'(0x00AF)')
if __name__=='__main__':unittest.main()
