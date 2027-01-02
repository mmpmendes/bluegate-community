import unittest,json
from unittest.mock import patch
from column_direct_null_normal_web import expected_sql,Bridge,LegacySqlLab,LegacyPgLab,PG_LABEL,PG_EVIDENCE,PG_BASIC,SQL_LABEL,SQL_EVIDENCE,sql_terminal_diagnostic,sql_endpoint_diagnostic,sql_failure_readback
from column_widen_normal_web import command_matches
class H:LAB='offline'
class DirectNullWebTests(unittest.TestCase):
    def test_pg_direct_exact_only_and_legacy_distinct(self):
        class Lab:
            pg=True
            def qname(self,n):return 'bg_id_scope.'+n
        l=Lab()
        new=expected_sql(l,'target','integer',True)
        legacy=expected_sql(l,'target','integer',True,True)
        self.assertEqual(new,'ALTER TABLE ONLY bg_id_scope.target ALTER COLUMN n SET NOT NULL;')
        self.assertEqual(legacy,'ALTER TABLE bg_id_scope.target ALTER COLUMN n SET NOT NULL;')
        self.assertFalse(command_matches(legacy,new))
        self.assertFalse(command_matches(new+'\nUPDATE bg_id_scope.target SET n=1;',new))
    def test_sql_preserves_type_and_collation_exactly(self):
        class Lab:
            pg=False
            def qname(self,n):return 'dbo.'+n
        e=expected_sql(Lab(),'target','nvarchar(12) COLLATE Latin1_General_100_CI_AS_SC',False)
        self.assertTrue(command_matches('ALTER TABLE [dbo].[target] ALTER COLUMN [payload] nvarchar(12) COLLATE Latin1_General_100_CI_AS_SC NULL;',e))
        self.assertFalse(command_matches(e.replace('nvarchar(12)','nvarchar(8)'),e))
        self.assertFalse(command_matches(e.replace('_SC',''),e))
        self.assertFalse(command_matches(e.replace(' NULL;',' NOT NULL;'),e))
    def test_legacy_profile_kept_separate(self):
        for acl in (False,True):
            a=LegacySqlLab(H(),acl);b=LegacyPgLab(H(),acl)
            self.assertEqual(len(a.cases),2)
            self.assertTrue(all(c.acl==acl and c.kind=='int' and not c.indexed for c in a.cases))
            self.assertEqual(len(b.legacy_names),2);self.assertEqual(b.acl,acl)
    def test_new_explicit_acl_scope_distinguished(self):
        from sql_direct_nullability_typed_native import CASES
        from sql_direct_nullability_family_typed_native import CASES as families
        self.assertTrue(any(c.acl and c.indexed for c in CASES))
        self.assertTrue(any(c.acl and c.tight for c in families))
        self.assertTrue(any(c.acl and not c.tight for c in families))
        self.assertTrue(Bridge(SQL_LABEL,SQL_EVIDENCE,'ok',True).owner_reader)
    def test_distinct_native_evidence_fields(self):
        a=Bridge(PG_LABEL,PG_EVIDENCE,PG_BASIC)
        b=Bridge(SQL_LABEL,SQL_EVIDENCE,'ok')
        self.assertNotEqual(a.evidence,b.evidence)
        self.assertFalse(a.owner_reader);self.assertFalse(b.owner_reader)

class SqlIncompatibleExactTerminalTests(unittest.TestCase):
    def test_locked_preflight_receipt_and_consumed_retry(self):
        from column_direct_null_normal_web import negative,SQL_INCOMPATIBLE_CODE
        class Lab:
            pg=False
            def qname(self,n):return 'dbo.'+n
            class h:
                @staticmethod
                def check(ok,message):assert ok,message
        class Api:
            def __init__(self,code):self.code=code;self.consumed=0
            def compare(self,mode):pass
            def req(self,path,payload):assert path=='apply';return 202,{}
            def wait(self):return {'applyOutcome':{'state':'rejected','changes':0,'code':self.code}}
            def assert_consumed(self,r,writer):self.consumed+=1
        c='bg_sql_null_incompatible';bridge=Bridge(SQL_LABEL,SQL_EVIDENCE,'ok',True)
        r={'eligible':True,'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'confirm','ddl':{'sql':expected_sql(Lab(),c,'int',True),SQL_EVIDENCE:'f'*64}}
        with patch('column_direct_null_normal_web.find',return_value={'state':'Different','differenceId':'id'}),patch('column_direct_null_normal_web.preview',return_value=(202,{}, {'changes':[]},r)):
            api=Api(SQL_INCOMPATIBLE_CODE);negative(api,Lab(),c,'writer',lambda:('exact-old-data',),True,bridge)
            self.assertEqual(api.consumed,1)
            for wrong in ('native_nullability_historical_null','native_direct_nullability_pre:native_nullability_stale','native_direct_nullability_pre:sql_515'):
                api=Api(wrong)
                with self.assertRaises(AssertionError):negative(api,Lab(),c,'writer',lambda:('exact-old-data',),True,bridge)
                self.assertEqual(api.consumed,0)
    def test_single_incompatible_case_filter(self):
        from sql_direct_nullability_typed_native import CASES
        selected=tuple(c for c in CASES if c.name=='bg_sql_null_incompatible')
        self.assertEqual(len(selected),1);self.assertTrue(selected[0].incompatible)

class SqlDirectFailureTests(unittest.TestCase):
    def snapshot(self,catalog='old',rows=('SECRET-ROW',),physical='id'):
        return ((('SECRET-CATALOG',('security','sid'),'sentinel',()),'SECRET-MARKER'),(('fixture',physical,3,catalog,rows),))
    def test_safe_actual_terminal(self):
        result=sql_terminal_diagnostic({'state':'rejected','changes':0,'code':'native_direct_nullability_review','message':'SECRET-CREDENTIAL'},'committed','ok',1)
        self.assertEqual(result['actual'],{'state':'rejected','code':'native_direct_nullability_review','unrecognizedCodeSha256':None,'changes':0})
        self.assertEqual(result['expected']['changes'],1)
        self.assertNotIn('SECRET-CREDENTIAL',json.dumps(result))
        unrecognized=sql_terminal_diagnostic({'state':'unknown','changes':0,'code':'SECRET-CODE'},'committed','ok',1)
        self.assertIsNone(unrecognized['actual']['code'])
        self.assertNotIn('SECRET-CODE',json.dumps(unrecognized))
    def test_full_native_snapshot_exact_comparison(self):
        a=self.snapshot();b=self.snapshot(catalog='new')
        result=sql_endpoint_diagnostic(a,b)
        self.assertFalse(result['fullStateEqual'])
        self.assertFalse(result['allNativeLogicalCatalogEqual'])
        self.assertTrue(result['allCompleteRowsEqual'] and result['allNativePhysicalEqual'] and result['globalSecurityEqual'])
        self.assertNotIn('SECRET',json.dumps(result))
    def test_target_failure_readback_does_not_skip_other_endpoints(self):
        a=self.snapshot();calls=[]
        class Lab:
            names=('source','target')
            def state_columns(self,node,names):
                calls.append(node)
                if node=='target':raise RuntimeError('SECRET')
                return a
        result=sql_failure_readback(Lab(),'fixture',('fixture',),a,a,a,'restore','components')
        self.assertEqual(calls,['target','source','restore'])
        self.assertFalse(result['target']['observed'])
        self.assertTrue(result['source']['fullStateEqual'] and result['restore']['fullStateEqual'])
        self.assertNotIn('SECRET',json.dumps(result))
    def test_components_read_failure_retains_independent_state(self):
        a=self.snapshot();b=self.snapshot(catalog='new')
        class Lab:
            names=('source','target')
            def state_columns(self,node,names):return {'target':b,'source':b,'restore':a}[node]
            def components(self,node,name):raise RuntimeError('SECRET-COMPONENT')
        result=sql_failure_readback(Lab(),'fixture',('fixture',),a,b,a,'restore','old')
        self.assertTrue(result['target']['observed'])
        self.assertTrue(result['target']['selectedNativeDesiredCatalogEqual'])
        self.assertTrue(result['target']['selectedCompleteRowsEqual'])
        self.assertFalse(result['target']['selectedComponentsObserved'])
        self.assertNotIn('SECRET',json.dumps(result))

if __name__=='__main__':unittest.main()
