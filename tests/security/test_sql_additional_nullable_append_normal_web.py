import unittest
from sql_additional_nullable_append_normal_web import WebLab,expected_sql,expected_display,POSITIVES,FINITE,EVIDENCE,VARIABLE
class H:LAB='offline'
class AdditionalSqlWebTests(unittest.TestCase):
    def test_exact_additional_nine(self):
        sql=expected_sql(POSITIVES[0]);self.assertEqual(sql.count(' NULL'),9)
        self.assertIn('[tail_float] float(53) NULL',sql)
        self.assertIn('[tail_nvmax] nvarchar(max) COLLATE Latin1_General_100_CI_AS_SC NULL',sql)
        self.assertIn('[tail_bmax] varbinary(max) NULL',sql)
        self.assertTrue(expected_display(POSITIVES[0]).endswith(sql+'\n'))
    def test_variable_suffix_order_and_multiplicity(self):
        singleton,subset,repeated=VARIABLE
        self.assertEqual(expected_sql(singleton).count(' NULL'),1)
        sql=expected_sql(subset)
        self.assertEqual(sql.count(' NULL'),4)
        self.assertLess(sql.index('tail_nvmax'),sql.index('tail_money'))
        self.assertLess(sql.index('tail_money'),sql.index('tail_real'))
        self.assertEqual(expected_sql(repeated).count('real NULL'),2)
        lab=WebLab(H());self.assertEqual(lab.qname(singleton.name),'dbo.'+singleton.name)
        self.assertEqual(len(lab.prefix(singleton)),3);self.assertIn('nvarchar(8)',lab.prefix(singleton)[2])
    def test_previous_finite_label_stays_separate(self):
        lab=WebLab(H());self.assertIn('smallint NULL',lab.exact_expected_sql(FINITE,False))
        self.assertEqual(EVIDENCE,'sqlAdditionalAppendEvidenceSha256')
if __name__=='__main__':unittest.main()
