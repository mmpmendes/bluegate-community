import unittest
from column_default_native_reference import DefaultLab, SQL_CASES, PG_CASES, rows_exact

class LiteralReferenceTests(unittest.TestCase):
    def lab(self,pg):
        lab=object.__new__(DefaultLab);lab.pg=pg;lab.schema='bg_id_scope' if pg else 'dbo'
        lab.cases=PG_CASES if pg else SQL_CASES;return lab

    def test_manifest_families(self):
        families={'boolean','uuid','unicode','binary','numeric','temporal'}
        for cases in (SQL_CASES,PG_CASES):
            self.assertEqual({c.family for c in cases},families)
            self.assertEqual(len(cases),len({c.name for c in cases}))
        self.assertTrue(all(c.send for c in PG_CASES))

    def test_required_missing_and_future_different_sql(self):
        for pg in (False,True):
            lab=self.lab(pg)
            for c in lab.cases:
                required=lab.add(c,'payload',True,True)
                no_default=lab.add(c,'no_default',True,False)
                nullable=lab.add(c,'future_value',False,False)
                future=lab.set_default(c)
                self.assertIn('NOT NULL',required)
                self.assertIn(c.literal,required)
                self.assertNotIn('DEFAULT',no_default)
                self.assertNotIn('DEFAULT',nullable)
                self.assertIn(c.literal,future)
                self.assertNotIn('UPDATE ',future)
                self.assertIn('SET DEFAULT' if pg else ' FOR future_value',future)

    def test_with_values_is_separate_sql_case(self):
        lab=self.lab(False);c=lab.cases[0]
        self.assertIn(' WITH VALUES;',lab.add(c,'filled_value',False,True,True))
        self.assertNotIn('WITH VALUES',lab.add(c,'payload',True,True))
        pg=self.lab(True)
        with self.assertRaises(AssertionError):pg.add(pg.cases[0],'filled_value',False,True,True)

    def test_source_omits_default_columns(self):
        for pg in (False,True):
            lab=self.lab(pg)
            for c in lab.cases:
                self.assertIn('(id,old_value) VALUES (99,17)',lab.probe(c))
                self.assertIn('payload',lab.create_case(c,True))
                self.assertNotIn('payload',lab.create_case(c,False))

    def test_exact_tuple_framing(self):
        self.assertEqual(rows_exact('V00:N:Vff\nV00:N:Vff\nV01:V00:V',3),
                         (('V00','N','VFF'),('V00','N','VFF'),('V01','V00','V')))
        with self.assertRaises(AssertionError):rows_exact('V0:N',2)
        with self.assertRaises(AssertionError):rows_exact('V00:N',3)

if __name__=='__main__':unittest.main()
