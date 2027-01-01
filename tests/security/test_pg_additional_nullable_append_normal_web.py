import unittest
from pg_additional_nullable_append_normal_web import WebLab,expected_sql,LEGACY,EVIDENCE,TERMINAL
import pg_additional_nullable_append_native as P
class H:LAB='offline'
class AdditionalWebTests(unittest.TestCase):
    def test_exact_five_or_six_ordered(self):
        lab=WebLab(H(),'PostgreSql')
        a=expected_sql(lab,P.CASES[0]);b=expected_sql(lab,P.CASES[1])
        self.assertEqual(len(a.splitlines()),5);self.assertEqual(len(b.splitlines()),6)
        self.assertIn('pg_catalog.float4 NULL;',a)
        self.assertIn('interval day to second(3) NULL;',a)
        self.assertIn('interval year to month NULL;',a)
        self.assertTrue(b.endswith('pg_catalog.text NULL;'))
    def test_legacy_int_control_excluded(self):
        lab=WebLab(H(),'PostgreSql')
        self.assertIn('integer NULL',lab.exact_expected_sql(LEGACY,True))
        self.assertEqual(EVIDENCE,'pgAdditionalAppendEvidenceSha256')
        self.assertEqual(TERMINAL,'pg_additional_nullable_append_commit_verified')
if __name__=='__main__':unittest.main()
