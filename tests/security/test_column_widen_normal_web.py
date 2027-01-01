import unittest
from column_widen_normal_web import Bridge, WebWidenLab, command_matches, apply_body, rewrite, LEGACY, REVERSE, STALE
from column_widen_native_reference import SQL_CASES, PG_CASES

class H:LAB='offline'

class WidenWebTests(unittest.TestCase):
    def test_exact_single_sql_command(self):
        e='ALTER TABLE dbo.t ALTER COLUMN payload nvarchar(32) COLLATE C NULL;'
        self.assertTrue(command_matches('THROW 50000;\nALTER TABLE [dbo].[t] ALTER COLUMN [payload] nvarchar(32) COLLATE C NULL;',e))
        self.assertFalse(command_matches(e+'\nDROP TABLE dbo.t;',e))
        self.assertFalse(command_matches(e+'\nALTER TABLE dbo.u ALTER COLUMN x int NULL;',e))
        self.assertFalse(command_matches(e.replace('nvarchar(32)','nvarchar(8)'),e))
        self.assertFalse(command_matches(e.replace(' COLLATE C',' COLLATE D'),e))
        self.assertFalse(command_matches(e.replace(' NULL;',' NOT NULL;'),e))
    def test_exact_pg_display_and_rewrite(self):
        e='ALTER TABLE s.t ALTER COLUMN payload TYPE pg_catalog.int4;'
        self.assertTrue(command_matches('-- '+e,e,True))
        self.assertFalse(command_matches(e.replace('int4','int8'),e))
        self.assertFalse(command_matches(e+'\nUPDATE s.t SET payload=0;',e))
    def test_bridge_requires_explicit_evidence_rewrite_contract(self):
        b=Bridge('newEvidence','typed label','verified','rewriteConfirmed','ddl.rewriteRequired')
        self.assertTrue(b.effect({'ddl':{'rewriteRequired':True}}))
        self.assertFalse(b.effect({'ddl':{'rewriteRequired':False}}))
        with self.assertRaises(AssertionError):b.effect({'ddl':{}})
        sql=Bridge('e','label','ok','physicalRewriteConfirmed','ddl.rewrite',True,None)
        self.assertIsNone(sql.effect({'ddl':{}}))
        self.assertTrue(sql.effect({'ddl':{'rewrite':True}}))
        with self.assertRaises(AssertionError):sql.effect({})
        with self.assertRaises(AssertionError):Bridge('evidence','label','ok','x','bad path')
        with self.assertRaises(AssertionError):Bridge('evidence','label','ok','x','required',True,True)
    def test_apply_only_explicit_rewrite_consent(self):
        b=Bridge('e','label','ok','rewriteConfirmed','ddl.needsRewrite')
        r={'revisionId':'rev','reviewHash':'r','planHash':'p','confirmation':'confirm'}
        self.assertTrue(apply_body(r,'writer',b,True,SQL_CASES[3])['rewriteConfirmed'])
        self.assertFalse(apply_body(r,'writer',b,True,SQL_CASES[3],False)['rewriteConfirmed'])
        self.assertFalse(apply_body(r,'writer',b,True,SQL_CASES[0])['rewriteConfirmed'])
        self.assertNotIn('rewriteConfirmed',apply_body(r,'writer',b,False,SQL_CASES[0]))
    def test_cases_match_native_reference(self):
        a=WebWidenLab(H(),'SqlServer');b=WebWidenLab(H(),'PostgreSql')
        self.assertEqual(a.cases[:5],SQL_CASES[:5])
        self.assertEqual(b.cases[:2],PG_CASES[:2])
        for lab in (a,b):
            self.assertEqual([c.name for c in lab.cases[-3:]],[LEGACY,REVERSE,STALE])
            self.assertFalse(rewrite(lab.legacy))
            self.assertEqual(lab.reverse.new_type,lab.cases[0].old_type)
            self.assertEqual(lab.stale.old_type,lab.cases[0].old_type)
if __name__=='__main__':unittest.main()
