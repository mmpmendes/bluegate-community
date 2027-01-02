import unittest
from types import SimpleNamespace
import pg_preserve_history_default_normal_web as W
import pg_preserve_history_default_native as N

class PreserveHistoryDefaultNormalWebTest(unittest.TestCase):
    def test_exact_order_and_types(self):
        lab=SimpleNamespace(schema='s',fields=lambda n:N.FIELDS)
        q=W.expected_commands(lab,N.CASES[1])
        self.assertEqual(len(q),8)
        self.assertTrue(all(' ADD COLUMN ' in x and x.endswith(' NULL;') and 'DEFAULT' not in x for x in q[:4]))
        self.assertTrue(all(' SET DEFAULT ' in x for x in q[4:]))
        self.assertEqual(q[0],'ALTER TABLE "s"."bg_preserve_hist_mixed" ADD COLUMN "p_int" pg_catalog.int4 NULL;')
        self.assertEqual(q[-1],'ALTER TABLE "s"."bg_preserve_hist_mixed" ALTER COLUMN "p_bool" SET DEFAULT true;')
    def test_explicit_intent_precedes_preview(self):
        class Fake:
            def req(self,path,body):
                self.path=path;self.body=body;return 409,{'code':'closed'}
        api=Fake();self.assertEqual(W.explicit_preview(api,['b','a'])[0],409)
        self.assertEqual(api.body,{'mode':'ddl','selected':['b','a'],'historicalDefaultIntent':W.INTENT})
        self.assertEqual(W.explicit_preview(api,['a'],intent='fill_new_nullable_rows_with_default')[0],409)
        self.assertNotEqual(api.body['historicalDefaultIntent'],W.INTENT)
