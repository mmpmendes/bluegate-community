import unittest
from column_existing_default_fill_normal_web import commands,fill_body,fill_history_preserved,PG_LITERALS,SQL_EFFECT,SQL_COUNT,PG_COUNT,LEGACY_PG_NAMES,LEGACY_PG
from sql_broad_existing_default_fill_native import CASES

class Lab:
    schema='bg_id_scope'
    pg=True

class FillWebTests(unittest.TestCase):
    def test_exact_pg_fill_only_null(self):
        self.assertEqual(commands(Lab(),'fixture'),'UPDATE ONLY "bg_id_scope"."fixture" SET "n" = DEFAULT WHERE "n" IS NULL;\nALTER TABLE ONLY "bg_id_scope"."fixture" ALTER COLUMN "n" SET NOT NULL;')
        self.assertIn("E'é '' value '",PG_LITERALS['bg_broad_fill_text'])
        self.assertEqual(PG_LITERALS['bg_broad_fill_bytes'],r"E'\\xff00ff'::pg_catalog.bytea")
    def test_sql_null_only_and_declared_type(self):
        lab=Lab();lab.pg=False;c=next(x for x in CASES if x.collation)
        sql=commands(lab,c.name,c)
        self.assertIn('WHERE [payload] IS NULL;',sql)
        self.assertIn(c.typ+' COLLATE '+c.collation+' NOT NULL;',sql)
        self.assertNotIn('WITH VALUES',sql)
    def test_legacy_multi_difference_witnesses_separate(self):
        self.assertEqual(LEGACY_PG_NAMES[0],LEGACY_PG)
        self.assertEqual(len(set(LEGACY_PG_NAMES)),3)
    def test_native_fill_web_attribute_revision(self):
        a={'notnull':False,'version':['pg_attver=7'],'attrXmin':'1','attrCtid':'(1,1)','defXmin':'2','defCtid':'(2,1)','defaultOid':8,'rawDefault':'const','missing':'{8}','hasMissing':True}
        b={**a,'notnull':True,'attrXmin':'3','attrCtid':'(1,2)'}
        self.assertTrue(fill_history_preserved(a,b,False))
        self.assertFalse(fill_history_preserved(a,{**b,'version':['pg_attver=8']},False))
        self.assertFalse(fill_history_preserved(a,{**b,'attrCtid':a['attrCtid']},False))
        self.assertFalse(fill_history_preserved(a,{**b,'defXmin':'4'},False))
        self.assertFalse(fill_history_preserved(a,{**b,'missing':'{0}'},False))
        self.assertTrue(fill_history_preserved(a,b,True))
    def test_echo_exact_sql_only(self):
        r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'confirm','ddl':{SQL_EFFECT:'f'*64,SQL_COUNT:2,PG_COUNT:2}}
        b=fill_body(r,'writer',False,False)
        self.assertEqual(b[SQL_EFFECT],'f'*64);self.assertEqual(b[SQL_COUNT],2)
        self.assertTrue(b['existingRowsConfirmed'])
        for pg,legacy in ((True,False),(True,True),(False,True)):
            b=fill_body(r,'writer',pg,legacy)
            self.assertNotIn(SQL_EFFECT,b);self.assertNotIn(SQL_COUNT,b);self.assertNotIn(PG_COUNT,b)
        self.assertEqual(fill_body(r,'writer',False,False,**{SQL_COUNT:3})[SQL_COUNT],3)
    def test_redacted_terminal_diagnostic(self):
        from column_existing_default_fill_normal_web import safe_status
        a=safe_status({'state':'failed','hasPreview':False,'message':'Operation failed (InvalidOperationException); no SQL executed.'})
        self.assertEqual(a['errorType'],'InvalidOperationException');self.assertFalse(a['hasPreview'])
        b=safe_status({'state':'blocked','message':'pg_native_fill_product_no_nulls: secret message','applyOutcome':{'state':'rejected','code':'guard_denied','changes':0}})
        self.assertEqual(b['blockedCode'],'pg_native_fill_product_no_nulls');self.assertEqual(b['terminalCode'],'guard_denied');self.assertNotIn('secret',str(b))
if __name__=='__main__':unittest.main()
