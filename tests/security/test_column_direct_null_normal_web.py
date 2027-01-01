import unittest
from column_direct_null_normal_web import expected_sql,Bridge,LegacySqlLab,LegacyPgLab,PG_LABEL,PG_EVIDENCE,PG_BASIC,SQL_LABEL,SQL_EVIDENCE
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
if __name__=='__main__':unittest.main()
