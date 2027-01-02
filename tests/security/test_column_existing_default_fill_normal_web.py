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
    def test_additional_sql_fill_exact_two_typed_statements(self):
        from sql_additional_existing_default_fill_typed_native import CASES as ADDITIONAL
        lab=Lab();lab.pg=False;lab.additional=True
        c=next(x for x in ADDITIONAL if x.name=='bg_af_nvmax')
        self.assertEqual(commands(lab,c.name,c),
            'UPDATE [dbo].[bg_af_nvmax] SET [n] = DEFAULT WHERE [n] IS NULL;\nALTER TABLE [dbo].[bg_af_nvmax] ALTER COLUMN [n] nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC NOT NULL;')
        self.assertEqual(sum(not x.reject for x in ADDITIONAL),9)
        self.assertEqual(sum(x.reject for x in ADDITIONAL),4)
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
    def test_negative_read_access_provisioned_before_web_observation(self):
        from column_existing_default_fill_normal_web import seed_pg
        class H:
            def check(self,value,msg):assert value
        class L:
            h=H();names=('source','target');schema='synthetic'
            def qname(self,name):return 'synthetic.'+name
            def tx(self,node,sql,outcome):self.calls.append((node,sql,outcome))
            def login(self,node,sql,user):self.reads.append((node,sql,user));return 't'
        class M:
            NEG=('no_default','no_nulls','mismatch')
            @staticmethod
            def seed(lab,name):lab.calls.append(('seed',name,'fresh'))
        lab=L();lab.calls=[];lab.reads=[];seed_pg(lab,M,('positive',))
        self.assertEqual(lab.calls[0],('seed','positive','fresh'))
        self.assertEqual(len(lab.calls),9);self.assertEqual(len(lab.reads),6)
        self.assertEqual(sum('GRANT USAGE ON SCHEMA synthetic' in s for _,s,_ in lab.calls[1:]),2)
        self.assertEqual(sum('GRANT SELECT ON synthetic.' in s for _,s,_ in lab.calls[1:]),6)
        self.assertTrue(all('TO dbcmp_reader' in s and 'UPDATE' not in s for _,s,_ in lab.calls[1:]))
        self.assertTrue(all('count(*)=1 AND NOT has_table_privilege' in s and "'UPDATE'" in s and u=='dbcmp_reader' for _,s,u in lab.reads))
if __name__=='__main__':unittest.main()
