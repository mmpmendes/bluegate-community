import unittest
from sql_additional_direct_null_normal_web import expected_sql,expected_script,DRAFT,LABEL,EVIDENCE,PHYSICAL,direct_body
from sql_additional_direct_null_typed_native import CASES
class AdditionalDirectWebOracleTests(unittest.TestCase):
    def test_exact_native_same_type_both_directions(self):
        c=next(x for x in CASES if x.name=='bg_adn_nvmax_tight');d=next(x for x in CASES if x.name=='bg_adn_nvmax_relax')
        self.assertEqual(expected_sql(c),'ALTER TABLE [dbo].[bg_adn_nvmax_tight] ALTER COLUMN [n] nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC NOT NULL;')
        self.assertEqual(expected_sql(d),'ALTER TABLE [dbo].[bg_adn_nvmax_relax] ALTER COLUMN [n] nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC NULL;')
        for c in CASES:
            script=expected_script(c);self.assertEqual(script.count('ALTER TABLE'),1);self.assertIn("THROW 50000, 'Application-only review",script)
            self.assertNotIn('UPDATE',script);self.assertNotIn('DROP TABLE',script)
    def test_distinct_opaque_label_and_existing_exact_evidence(self):
        self.assertNotEqual(DRAFT,LABEL);self.assertIn('additional',DRAFT);self.assertIn('additional',LABEL)
        self.assertEqual(EVIDENCE,'sqlNativeNullabilityEvidenceSha256')
    def test_exact_direct_physical_consent_echo_only(self):
        r={'revisionId':'r','reviewHash':'h','planHash':'p','confirmation':'c','ddl':{PHYSICAL:True}}
        self.assertTrue(direct_body(r,'writer')['physicalRewriteConfirmed'])
        self.assertFalse(direct_body(r,'writer',physicalRewriteConfirmed=False)['physicalRewriteConfirmed'])
        r['ddl']={}
        self.assertFalse(direct_body(r,'writer')['physicalRewriteConfirmed'])
        self.assertNotIn('existingRowsConfirmed',direct_body(r,'writer'))
if __name__=='__main__':unittest.main()
