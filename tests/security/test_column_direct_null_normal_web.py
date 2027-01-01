import unittest,json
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
