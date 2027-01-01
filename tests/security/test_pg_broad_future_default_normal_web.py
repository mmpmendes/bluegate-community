import unittest
from pg_broad_future_default_normal_web import Lab,CASE,NEG,expected_sql,SELECTOR
from pg_broad_default_normal_web import SELECTOR as ADD_SELECTOR
class H:LAB='offline'
class FutureDefaultWebTests(unittest.TestCase):
    def test_exact_future_only_sql(self):
        lab=Lab(H(),'PostgreSql')
        self.assertEqual(expected_sql(lab),f'ALTER TABLE "{lab.schema}"."{CASE}" ALTER COLUMN "value" SET DEFAULT E\'new future\'::pg_catalog.text;')
        self.assertNotIn('ADD COLUMN',expected_sql(lab))
        self.assertNotIn('UPDATE',expected_sql(lab))
    def test_independent_selector_and_negatives(self):
        self.assertNotEqual(SELECTOR,ADD_SELECTOR)
        self.assertEqual(len(NEG),2)
        lab=Lab(H(),'PostgreSql')
        self.assertNotEqual(lab.qname(NEG[0]),lab.qname(NEG[1]))
        self.assertEqual(lab.fields(CASE)[0].name,'value')
if __name__=='__main__':unittest.main()
