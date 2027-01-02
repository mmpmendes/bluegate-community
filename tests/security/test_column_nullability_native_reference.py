import unittest
from column_nullability_native_reference import NullabilityLab, SQL_CASES, PG_CASES
from column_widen_native_reference import canonical_rows

class NullabilityManifestTests(unittest.TestCase):
    def lab(self,pg):
        # Only pure SQL generation; no Docker or live connection.
        lab=object.__new__(NullabilityLab)
        lab.pg=pg;lab.schema='bg_id_scope' if pg else 'dbo'
        lab.cases=PG_CASES if pg else SQL_CASES
        return lab

    def test_families_and_unique_names(self):
        for cases in (SQL_CASES,PG_CASES):
            self.assertEqual(len(cases),len({c.name for c in cases}))
            self.assertTrue({'uuid','unicode','binary','numeric','temporal','empty-heap'} <= {c.family for c in cases})
            self.assertTrue(all(c.old_type==c.new_type and c.with_id and c.nullable for c in cases))

    def test_two_directions_change_only_nullability(self):
        for pg in (False,True):
            lab=self.lab(pg)
            for c in lab.cases:
                tighten,relax=lab.alter(c,True),lab.alter(c,False)
                self.assertNotIn('UPDATE ',tighten)
                self.assertNotIn('DEFAULT ',tighten)
                self.assertNotIn('DROP TABLE',relax)
                self.assertEqual(tighten.replace('SET NOT NULL','DROP NOT NULL') if pg else tighten.replace('NOT NULL','NULL'),relax)

    def test_empty_and_compatible_populated(self):
        for pg in (False,True):
            lab=self.lab(pg)
            for c in lab.cases:
                sql,count=lab.seed(c,False)
                if c.family=='empty-heap':
                    self.assertEqual((sql,count),('',0))
                else:
                    self.assertEqual(count,len(c.old_values)+1)
                    self.assertNotIn('NULL',sql)
                self.assertIn('9091,NULL',lab.insert_null(c))

    def test_strict_tuple_tokens(self):
        self.assertEqual(canonical_rows('1:V00\n1:V00\n9:N',True),('1:V00','1:V00','9:N'))
        self.assertEqual(canonical_rows('',True,0),())
        with self.assertRaises(AssertionError):canonical_rows('1:V0',True)

if __name__=='__main__':unittest.main()
