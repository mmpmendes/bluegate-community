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
    def test_negative_oracle_uses_actual_column_shapes_and_native_bytes(self):
        class Probe(Lab):
            def case_logical(self,node,name):
                return (node,name,'declaration')
            def admin(self,node,sql):
                self.queries.append((node,sql))
                return 'V00000001:N\nV00000001:N\nV00000002:V01' if 'int4send' in sql else 'raw catalog'
        lab=Probe(H(),'PostgreSql');lab.queries=[]
        state=lab.negative_state('target')
        self.assertEqual(len(state),2)
        for idx,(decl,rows,raw) in enumerate(state):
            self.assertEqual(decl,('target',NEG[idx],'declaration'))
            self.assertEqual(rows,('V00000001:N','V00000001:N','V00000002:V01'))
            self.assertEqual(raw,'raw catalog')
        self.assertIn('pg_catalog.textsend(value)',lab.queries[0][1])
        self.assertIn('pg_catalog.boolsend(value)',lab.queries[2][1])
        self.assertTrue(all('old_value' not in q for _,q in lab.queries))
        self.assertTrue(all('pg_attrdef' in lab.queries[i][1] for i in (1,3)))
if __name__=='__main__':unittest.main()
