import unittest,json
from sql_additional_literal_default_normal_web import CASES,canonical_literal,expected_sql,expected_display,expected_effect,approved,terminal,EFFECT,ROWS

def case(name):return next(c for c in CASES if c.name==name)
class AdditionalDefaultWebTests(unittest.TestCase):
    def test_exact_manifest_and_source_deparser(self):
        self.assertEqual(len(CASES),21)
        self.assertEqual(sum(c.reject for c in CASES),3)
        c=case('bg_ad_float_req')
        self.assertEqual(canonical_literal(c,'((9007199254740992.))'),'(9007199254740992.)')
        self.assertEqual(canonical_literal(c,'(9007199254740992)'),'(9007199254740992)')
        for bad in ('(9007199254740993.)','(9007199254740992+0)','(1e12)'):
            with self.assertRaises(AssertionError):canonical_literal(c,bad)
        c=case('bg_ad_money_req')
        self.assertEqual(canonical_literal(c,'(-((922337203685477.5808)))'),'(-922337203685477.5808)')
        with self.assertRaises(AssertionError):canonical_literal(case('bg_ad_round_real'),'(0.1)')
    def test_max_exact_literal_quote_spaces_and_native_type(self):
        c=case('bg_ad_vmax_req');literal=canonical_literal(c,"('ASCII '') ')")
        sql=expected_sql(c,literal)
        self.assertIn("DEFAULT ('ASCII '') ');",sql)
        self.assertIn('varchar(max) COLLATE Latin1_General_100_CI_AS_SC NOT NULL',sql)
        self.assertTrue(expected_display(c,literal).endswith(sql+'\n'))
        with self.assertRaises(AssertionError):canonical_literal(c,"('ASCII '')')")
        c=case('bg_ad_nvmax_req');literal=canonical_literal(c,"(N'Å漢𝄞 ')")
        self.assertIn("DEFAULT (N'Å漢𝄞 ')",expected_sql(c,literal))
        self.assertEqual(canonical_literal(case('bg_ad_bmax_req'),'(0x00af)'),'(0x00AF)')
    def test_required_only_effect(self):
        required=case('bg_ad_real_req');nullable=case('bg_ad_real_null')
        r={'revisionId':'x','reviewHash':'y','planHash':'z','confirmation':'confirm','ddl':{EFFECT:'f'*64,ROWS:3}}
        b=approved(r,'writer',required);self.assertEqual(b[ROWS],3);self.assertEqual(b[EFFECT],'f'*64);self.assertTrue(b['existingRowsConfirmed'])
        b=approved(r,'writer',nullable);self.assertNotIn(ROWS,b);self.assertNotIn(EFFECT,b);self.assertFalse(b['existingRowsConfirmed'])
        self.assertIn('3 linhas históricas',expected_effect(required,'(-1.25)'));self.assertIsNone(expected_effect(nullable,'(16.5)'))
    def test_terminal_diagnostic_redacts_raw_values(self):
        d=terminal({'state':'rejected','code':'additional_default_stale','changes':0,'message':'SECRET'},'committed','ok',1)
        self.assertEqual(d['actual']['code'],'additional_default_stale');self.assertEqual(d['actual']['changes'],0)
        self.assertNotIn('SECRET',json.dumps(d))
if __name__=='__main__':unittest.main()
