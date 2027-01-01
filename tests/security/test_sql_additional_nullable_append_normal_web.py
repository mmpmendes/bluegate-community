import unittest
from sql_additional_nullable_append_normal_web import WebLab,expected_sql,expected_display,POSITIVES,FINITE,EVIDENCE
class H:LAB='offline'
class AdditionalSqlWebTests(unittest.TestCase):
    def test_exact_additional_nine(self):
        sql=expected_sql(POSITIVES[0]);self.assertEqual(sql.count(' NULL'),9)
        self.assertIn('[tail_float] float(53) NULL',sql)
        self.assertIn('[tail_nvmax] nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC NULL',sql)
        self.assertIn('[tail_bmax] varbinary(max) NULL',sql)
        self.assertTrue(expected_display(POSITIVES[0]).endswith(sql+'\n'))
    def test_previous_finite_label_stays_separate(self):
        lab=WebLab(H());self.assertIn('smallint NULL',lab.exact_expected_sql(FINITE,False))
        self.assertEqual(EVIDENCE,'sqlAdditionalAppendEvidenceSha256')
if __name__=='__main__':unittest.main()
