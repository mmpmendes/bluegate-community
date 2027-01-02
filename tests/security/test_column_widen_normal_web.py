import unittest
import json
from column_widen_normal_web import Bridge, WebWidenLab, command_matches, safe_review_diagnostic, preview_failure, checked_preview, matrix_cases, SQL_LEGACY_CASES, PG_BIGINT, apply_body, rewrite, LEGACY, REVERSE, STALE
from column_widen_native_reference import SQL_CASES, SQL_EXTRA_INTEGER_CASES, PG_CASES
from pg_scalar_widen_extra_typed_native import EXTRA_CASES, ELIGIBLE as PG_EXTRA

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
    def test_historical_sql_literal_display(self):
        e='ALTER TABLE dbo.t ALTER COLUMN payload varchar(32) COLLATE C NULL;'
        wrapper="EXEC sys.sp_executesql N'ALTER TABLE [dbo].[t] ALTER COLUMN [payload] varchar(32) COLLATE C NULL;';"
        display="-- reviewed\nSET XACT_ABORT ON;\nBEGIN TRANSACTION;\n"+wrapper+"\nCOMMIT;"
        self.assertTrue(command_matches(display,e,True,True))
        for mutant in (display+'\n'+wrapper,display+'\nDROP TABLE dbo.u;',display.replace('varchar(32)','varchar(8)'),display.replace("NULL;';","NULL; DROP TABLE u;';"),display.replace("NULL;';","NULL;', @x=1;")):
            self.assertFalse(command_matches(mutant,e,True,True))
        self.assertFalse(command_matches(display,e,True,False))
    def test_review_diagnostics_no_runtime_guard_or_credentials(self):
        c=SQL_CASES[0]
        e='ALTER TABLE dbo.'+c.name+' ALTER COLUMN payload varchar(32) COLLATE C NULL;'
        p={'changes':[{'selectionGranularity':'Independent reviewed finite widening (fresh physical and statistics evidence required)'}]}
        r={'eligible':False,'destructive':False,'source':{'password':'SECRETSTRING'},'target':None,'reason':'endpoint SECRETSTRING','ddl':{'sql':"EXEC sys.sp_executesql N'IF SERVERPROPERTY(''ServerName'') = ''SECRETSTRING'' THROW 50000;\n"+e+"';",'wideningEvidenceSha256':'e'*64}}
        diag=safe_review_diagnostic(c,e,p,r)
        self.assertEqual(diag['observedAlterCommands'],[e])
        self.assertEqual(diag['wrapperCount'],1)
        self.assertTrue(diag['oldEvidencePresent'])
        self.assertNotIn('SECRETSTRING',json.dumps(diag))
        self.assertNotIn('e'*64,json.dumps(diag))
        self.assertIn('sha256',diag['reason'])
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
    def test_pg_canonical_numeric_temporal_sql(self):
        lab=WebWidenLab(H(),'PostgreSql')
        expected={'bg_col_widen_numeric':'pg_catalog.numeric(14,4)','bg_col_widen_numeric_neg':'pg_catalog.numeric(8,1)','bg_col_widen_numeric_pos':'pg_catalog.numeric(5,6)','bg_col_widen_time':'pg_catalog.time(6)','bg_col_widen_timestamp':'pg_catalog.timestamp(6)','bg_col_widen_timestamptz':'pg_catalog.timestamptz(6)'}
        for c in lab.cases:
            if c.name in expected:self.assertTrue(lab.expected_sql(c).endswith('TYPE '+expected[c.name]+';'))
    def test_explicit_sql_legacy_single_and_multi_scopes(self):
        lab=WebWidenLab(H(),'SqlServer')
        native=matrix_cases(lab,'admitted','native',None)
        self.assertEqual(len(native),9)
        self.assertFalse(set(x.name for x in native)&SQL_LEGACY_CASES)
        for name in SQL_LEGACY_CASES:
            self.assertEqual([x.name for x in matrix_cases(lab,'admitted','legacy-single',[name])],[name,REVERSE])
        self.assertEqual(set(x.name for x in matrix_cases(lab,'admitted','multi',None)),set(x.name for x in lab.cases))
        for requests in (None,['bg_sql_widen_varchar','bg_sql_widen_nvarchar'],['bg_sql_widen_varbinary']):
            with self.assertRaises(ValueError):matrix_cases(lab,'admitted','legacy-single',requests)
        with self.assertRaises(ValueError):matrix_cases(lab,'admitted','native',['bg_sql_widen_varchar'])
    def test_pg_legacy_and_stale_are_isolated(self):
        lab=WebWidenLab(H(),'PostgreSql')
        self.assertEqual([x.name for x in matrix_cases(lab,'admitted','legacy-single',[LEGACY])],[LEGACY,REVERSE])
        self.assertEqual([x.name for x in matrix_cases(lab,'admitted','stale-single',[STALE])],[STALE,REVERSE])
        self.assertEqual(len(matrix_cases(lab,'admitted','native',None)),9)
        for wrong in ([STALE],[LEGACY,STALE],None):
            with self.assertRaises(ValueError):matrix_cases(lab,'admitted','legacy-single',wrong)
        self.assertEqual(lab.legacy.old_type,'character varying(12)')
        self.assertEqual(lab.legacy.new_type,'character varying(48)')
    def test_preview_failure_redacts_native_messages(self):
        c=PG_CASES[0]
        diag=preview_failure(c,'terminal',202,{'state':'blocked','hasPreview':False,'code':'pg_varchar_review','message':'42501: permission denied on SECRET-CONNECTION'})
        self.assertEqual(diag['messageClass'],'permission_denied')
        self.assertEqual(diag['code'],'pg_varchar_review')
        self.assertNotIn('SECRET-CONNECTION',json.dumps(diag))
        self.assertIn('messageSha256',diag)
    def test_pg_bigint_narrow_web_recut_exact_only(self):
        lab=WebWidenLab(H(),'PostgreSql',True)
        selected=matrix_cases(lab,'admitted','bigint-single',[PG_BIGINT])
        self.assertEqual(len(selected),1)
        self.assertEqual(selected[0],next(c for c in PG_CASES if c.name==PG_BIGINT))
        self.assertTrue(rewrite(selected[0]))
        self.assertTrue(lab.expected_sql(selected[0]).endswith('TYPE pg_catalog.int8;'))
        self.assertFalse(selected[0].nullable)
        with self.assertRaises(ValueError):matrix_cases(lab,'admitted','bigint-single',None)
        with self.assertRaises(ValueError):matrix_cases(WebWidenLab(H(),'SqlServer'),'admitted','bigint-single',[PG_BIGINT])
    def test_extra_pg_cases_are_exact_and_isolated(self):
        lab=WebWidenLab(H(),'PostgreSql',include_extra=True)
        self.assertEqual(matrix_cases(lab,'admitted','pg-extra',None),EXTRA_CASES)
        n,i=EXTRA_CASES
        self.assertEqual(matrix_cases(lab,'closed','pg-extra',[i.name]),(i,))
        self.assertFalse(rewrite(n));self.assertTrue(rewrite(i))
        self.assertTrue(lab.expected_sql(n).endswith('TYPE pg_catalog.numeric(14,2);'))
        self.assertTrue(lab.expected_sql(i).endswith('TYPE pg_catalog.int8;'))
        for bad in ([PG_BIGINT],[i.name,i.name],[i.name,'bad']):
            with self.assertRaises(ValueError):matrix_cases(lab,'admitted','pg-extra',bad)
        with self.assertRaises(ValueError):matrix_cases(WebWidenLab(H(),'PostgreSql'),'admitted','pg-extra',None)
        with self.assertRaises(ValueError):matrix_cases(WebWidenLab(H(),'SqlServer'),'admitted','pg-extra',None)
    def test_extra_sql_integer_cases_exact_and_isolated(self):
        lab=WebWidenLab(H(),'SqlServer',include_sql_extra_integer=True)
        self.assertEqual(matrix_cases(lab,'admitted','sql-extra-integer',None),SQL_EXTRA_INTEGER_CASES+(lab.reverse,))
        for c in SQL_EXTRA_INTEGER_CASES:
            self.assertEqual(matrix_cases(lab,'closed','sql-extra-integer',[c.name]),(c,lab.reverse))
            self.assertTrue(rewrite(c))
            self.assertTrue(lab.expected_sql(c).endswith(c.new_type+(' NULL;' if c.nullable else ' NOT NULL;')))
        c=SQL_EXTRA_INTEGER_CASES[0]
        for wrong in ([SQL_CASES[0].name],[c.name,c.name],[c.name,'bad']):
            with self.assertRaises(ValueError):matrix_cases(lab,'admitted','sql-extra-integer',wrong)
        for engine in ('SqlServer','PostgreSql'):
            with self.assertRaises(ValueError):matrix_cases(WebWidenLab(H(),engine),'admitted','sql-extra-integer',None)

    def test_cases_match_native_reference(self):
        a=WebWidenLab(H(),'SqlServer');b=WebWidenLab(H(),'PostgreSql')
        self.assertEqual(a.cases[:-3],SQL_CASES)
        self.assertEqual(b.cases[:-3],tuple(c for c in PG_CASES if c.name!='bg_col_widen_bigint'))
        self.assertEqual(len(a.cases[:-3]),10)
        self.assertEqual(len(b.cases[:-3]),8)
        self.assertTrue(rewrite(SQL_CASES[-1]))
        self.assertTrue(rewrite(PG_CASES[3]))
        self.assertFalse(rewrite(PG_CASES[-1]))
        for lab in (a,b):
            self.assertEqual([c.name for c in lab.cases[-3:]],[LEGACY,REVERSE,STALE])
            self.assertFalse(rewrite(lab.legacy))
            self.assertEqual(lab.reverse.new_type,lab.cases[0].old_type)
            self.assertEqual(lab.stale.old_type,lab.cases[0].old_type)
if __name__=='__main__':unittest.main()
