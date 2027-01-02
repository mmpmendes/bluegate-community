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
        self.assertEqual(q[-3],'ALTER TABLE "s"."bg_preserve_hist_mixed" ALTER COLUMN "p_real" SET DEFAULT \'2.5\'::pg_catalog.float4;')
        self.assertEqual(q[-2],'ALTER TABLE "s"."bg_preserve_hist_mixed" ALTER COLUMN "p_bigint" SET DEFAULT \'8\'::pg_catalog.int8;')
        self.assertEqual(q[-1],'ALTER TABLE "s"."bg_preserve_hist_mixed" ALTER COLUMN "p_bool" SET DEFAULT true::pg_catalog.bool;')
    def test_explicit_intent_precedes_preview(self):
        class Fake:
            def req(self,path,body):
                self.path=path;self.body=body;return 409,{'code':'closed'}
        api=Fake();self.assertEqual(W.explicit_preview(api,['b','a'])[0],409)
        self.assertEqual(api.body,{'mode':'ddl','selected':['b','a'],'historicalDefaultIntent':W.INTENT})
        self.assertEqual(W.explicit_preview(api,['a'],intent='fill_new_nullable_rows_with_default')[0],409)
        self.assertNotEqual(api.body['historicalDefaultIntent'],W.INTENT)

    def test_preview_diagnostic_retains_only_safe_terminal_fields(self):
        result=W.safe_preview_diagnostic(202,{'state':'blocked','message':'pg_preserve_history_default_target_reader: private connection','hasPreview':False},None,None)
        self.assertEqual(result,{'http':202,'state':'blocked','code':'pg_preserve_history_default_target_reader','hasPreview':False,'planReturned':False,'reviewReturned':False})
        self.assertIsNone(W.safe_preview_diagnostic(409,{'code':'secret private text'},None,None)['code'])

    def test_exact_script_and_label_diagnostic_is_safe(self):
        lab=SimpleNamespace(schema='s',fields=lambda n:N.FIELDS)
        q=W.expected_commands(lab,N.CASES[1]);script=W.SCRIPT_HEADER+'\n'+'\n'.join('-- '+x for x in q)+'\n'
        plan={'script':script,'changes':[{'selectionGranularity':W.LABEL}]*4}
        exact=W.command_diagnostic(lab,N.CASES[1],plan,q,True)
        self.assertTrue(exact['exactScript'] and exact['exactLabels']);self.assertEqual(exact['differences'],[])
        changed=W.command_diagnostic(lab,N.CASES[1],{**plan,'script':script.replace('true::pg_catalog.bool;','true;')},q,True)
        self.assertFalse(changed['exactScript']);self.assertEqual(changed['differences'][0]['line'],9)
        self.assertTrue(changed['differences'][0]['actual'].endswith('SET DEFAULT true;'))
        unsafe=W.command_diagnostic(lab,N.CASES[1],{**plan,'script':script+'private credential secret\n','changes':[{'selectionGranularity':'private secret'}]},q,True)
        self.assertNotIn('private',str(unsafe));self.assertFalse(unsafe['exactScript']);self.assertFalse(unsafe['exactLabels'])
