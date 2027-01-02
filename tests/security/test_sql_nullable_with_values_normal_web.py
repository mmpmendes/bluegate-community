"""Offline-only checks of explicit mode preview/approval fixture."""
import unittest
from unittest.mock import Mock
from sql_nullable_with_values_normal_web import CASES,INTENT,EFFECT,ROWS,expected_sql,expected_display,explicit_preview,explicit_body
class ExplicitIntentTests(unittest.TestCase):
    def test_exact_separate_ddl(self):
        for c in CASES[:7]:
            sql=expected_sql(c)
            self.assertIn(' NULL CONSTRAINT [DF_'+c.name+'] DEFAULT',sql)
            self.assertTrue(sql.endswith(' WITH VALUES;'))
            self.assertNotIn(' NOT NULL',sql)
            self.assertIn("THROW 50000, 'Application-only review",expected_display(c))
        self.assertIn('DEFAULT (-9223372036854775808) WITH VALUES',expected_sql(CASES[1]))
    def test_explicit_preview_binds_mode_not_apply(self):
        api=Mock();api.req.side_effect=[(202,{}),(200,{'planSha256':'p'}),(200,{'planHash':'p'})]
        api.wait.return_value={'state':'complete'}
        status,_,p,r=explicit_preview(api,'column')
        self.assertEqual(status,202);self.assertEqual(p['planSha256'],r['planHash'])
        self.assertEqual(api.req.call_args_list[0].args,('preview',{'mode':'ddl','selected':['column'],'historicalDefaultIntent':INTENT}))
        api=Mock();api.req.return_value=(409,{'code':'historical_default_intent'})
        self.assertEqual(explicit_preview(api,'column','unsupported')[0],409)
        api.wait.assert_not_called()
    def test_apply_requires_echo_of_exact_review_intent_effect_count(self):
        review={'revisionId':'rev','reviewHash':'hash','planHash':'p','confirmation':'confirm','ddl':{EFFECT:'a'*64,ROWS:3}}
        valid=explicit_body(review,'writer')
        self.assertEqual(valid['historicalDefaultIntent'],INTENT)
        self.assertEqual((valid[EFFECT],valid[ROWS],valid['existingRowsConfirmed']),('a'*64,3,True))
        self.assertEqual(explicit_body(review,'writer',historicalDefaultIntent=None)['historicalDefaultIntent'],None)
        self.assertEqual(explicit_body(review,'writer',sqlNullableWithValuesHistoricalRows=4)[ROWS],4)
if __name__=='__main__':unittest.main()
